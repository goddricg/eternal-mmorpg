"""Run from the repository root with Python + numpy. No scene or registry writes."""
from placement import Survey,rectangle_count,decoration_order,footprint,verify_slot
import unittest

class Checks(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.world=Survey()

    def test_mira(self):
        s=self.world
        a=s.vacant()
        self.assertEqual(len(s.anchors),41)
        self.assertEqual(int(s.walk.sum()),1039421)
        print('Supported non-water off-road blocked centers',int(s.free.sum()),
              'after conservative solid exclusions',int(a.sum()))
        for w,d in [(26,19),(19,26),(19,19)]:
            count=rectangle_count(a,w,d)
            print('Mira footprint',w,d,'candidate rectangles',count)
            self.assertEqual(count,0)

    def test_invalid_sites(self):
        for x,z in [(57.6,41.2),(105,68),(111,45),(64.56,53.02),(1,1)]:
            with self.assertRaises(ValueError):
                self.world.check((x,0,z),(3.34,3.6,2.49),0,'RW-UNI-01-001')
        with self.assertRaises(ValueError):
            verify_slot('RW-UNI-01-001','not_a_slot')

    def test_order_and_front(self):
        self.assertEqual(footprint((1,2,3),90),(3,2,1))
        self.assertEqual(decoration_order('A','B',[1,2,3]),decoration_order('A','B',[3,2,1]))

if __name__=='__main__':unittest.main()
